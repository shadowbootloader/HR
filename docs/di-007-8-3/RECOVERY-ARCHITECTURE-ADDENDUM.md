# Recovery architecture addendum

Tree read: `b1f83b36cd8ac456728066505955cfd3c11d612d`, which is the parent of audit commit `8548940d4ea318461e8958eff2ff8b4901a0492d`. The eight audit documents were not edited. No crash was executed. Statements marked **proven** are direct from source. Statements marked **inferred** follow from that order and were not observed at runtime.

The filesystem does not join a SQL Server transaction. This note does not claim a cross-resource atomic commit. It does not propose a distributed transaction.

## Evidence completeness review

The original audit correctly placed `SyncEmployeeAsync` before `BeginTransactionAsync` and `CommitAsync`, and `TryDelete` before `HardDeleteAsync`'s `SaveChangesAsync`. Those lines are unchanged: `EmployeeService.cs:237` then `:241` and `:246`; `:384` then `:388` and `:392`; `:555` then `:589`.

Gaps the original audit did not spell out:

- A staged file name is only `_staging/{guid}` (`FileStorageService.cs:220`, via `Stage` at `:81–84`). No table stores that guid, the employee id, or an operation id. After a crash, a leftover under `_staging/` cannot be tied back to an operation. **Proven** by the absence of any insert in `Stage` or `CopyInto`.
- `InterviewService.Promote` (`InterviewService.cs:68–73`) writes `employees/{id}/interviews/...` and does not call `DocumentLinkService`. `EmployeeService.cs` has no `InterviewRecord` reference. Hard delete can cascade the interview row (`PersonnelDbContext.cs:748`, `OnDelete(DeleteBehavior.Cascade)`) and still leave those files on disk. **Proven** that the service never deletes them. Whether the database cascade runs inside the same `SaveChangesAsync` as the employee delete is **inferred** from the EF mapping, not from a SQL trace.
- Department file deletion has one production caller: `DepartmentDetailPage.xaml.cs:232` calls `DepartmentService.DeleteAsync`, which calls `RemoveDepartmentAsync` at `DepartmentService.cs:292` before `SaveChangesAsync` at `:294`. Pages and cards only display `LogoPath` (`DepartmentDetailPage.xaml.cs:74`, `DepartmentsPage.xaml.cs:80`, `OrgChartPage.xaml.cs:52`, `DepartmentCardControl.xaml.cs:53–63`). They do not delete files.
- `DeleteUnreferenced` (`FileStorageService.cs:161–185`) still has no production caller. The only call is `FileStorageTests.cs:49`.

No correction reverses a claim in the original eight documents.

## Answers

### 1. Is Stage + Promote recoverable?

**Proven** sequence for an employee file:

1. UI copies the source with `ImagePicker` (`ImagePicker.cs:60`) or `InterviewInfo` (`InterviewInfo.xaml.cs:51` and `:58`) into `_staging/{guid}{ext}` (`FileStorageService.cs:81–84` and `:220–223`). The database is not written.
2. On save, `LinkAsync` (`DocumentLinkService.cs:130`) `File.Move`s that file to `employees/{employeeId}/{newGuid}{ext}` (`FileStorageService.cs:107–117`) or, if it is already under that folder, returns it unchanged (`:100–103`).
3. `RetireMissing` may `TryDelete` the previous file (`DocumentLinkService.cs:163`) in the same `SyncEmployeeAsync`, still before `BeginTransactionAsync` (`EmployeeService.cs:241` or `:388`).
4. `CommitAsync` is later (`EmployeeService.cs:246` or `:392`).

What survives, **inferred** from that order:

| Crash point | Staging file | Promoted file | Previous file | Database |
| --- | --- | --- | --- | --- |
| After stage, before save | Present, unreferenced | Absent | Untouched | No new row |
| During `File.Move` (`FileStorageService.cs:112`) | Depends on the OS move. Not proven | Depends on the OS move. Not proven | Untouched if retire has not run | Unchanged |
| After promote, before commit | Gone if the move completed (`:112`) | Present | May already be deleted (`DocumentLinkService.cs:163`) | Uncommitted. Rollback restores the old path while the old bytes may be gone |
| After commit | Gone | Present and referenced | Deleted only if retire already ran | Committed path |

Staging leftovers can be **seen** as files under `_staging/`. They cannot be **tied** to an employee or an operation. Nothing in `Stage`, `CopyInto`, or `Document` records the guid. A later `PersonFile.FileAddress` still equal to `_staging/...` would be a clue only if that address was committed, which the current save does not do: `SyncEmployeeAsync` rewrites `FileAddress` to the promoted path (`DocumentLinkService.cs:55`) before commit, and a rolled-back transaction does not keep that address.

So replacement is not recoverable to a known operation. The new bytes may exist as an orphan, and the previous valid bytes may already have been deleted.

### 2. Is a journal or outbox required?

A deterministic comparison of database rows to the filesystem is enough to **report** two sets after restart:

- Files under the store whose relative path is not referenced by a live `Document.StoredRelativePath`, `PersonFile.FileAddress`, `Department.LogoPath`, or `InterviewRecord.TranscriptPath` / `AudioPath`.
- Database paths whose `FullPath` (`FileStorageService.cs:120–135`) does not exist.

It is not enough to **guarantee** recovery of an in-flight replacement. After a crash the scan sees an end state. It cannot tell a `_staging/` file that the user still intended to save from one that was abandoned, and it cannot put back a file `RetireMissing` already deleted. There is no operation id to resume. **Proven** by the lack of any such row. **Inferred** that a scan cannot reconstruct intent that was never stored.

A durable operation row, written in the **same SQL transaction** as the employee or department commit, is required if the goal is guaranteed completion or compensation of that operation. That row is an outbox or operation journal. It is not required if the only goal is a report of orphans and missing files. Those are different goals. Choosing which goal is **PENDING ARCHITECT APPROVAL**.

### 3. Hard delete and department deletion

Employee hard delete, **proven**:

- `EmployeeRowControl.xaml.cs:200` calls `HardDeleteAsync`.
- `EmployeeService.cs:555` calls `RemoveEmployeeAsync` before `SaveChangesAsync` at `:589`. There is no `BeginTransactionAsync` on this method.
- `RemoveEmployeeAsync` (`DocumentLinkService.cs:91–94`) loads `Document` rows for the employee and calls `RemoveRows`.
- `RemoveRows` (`:167–177`) `RemoveRange`s the rows and `TryDelete`s each path immediately.
- `TryDelete` (`FileStorageService.cs:138–158`) returns false when the path is not under the root (`:141`) and otherwise `File.Delete`s the file and `.meta.json`. It does not catch `IOException` or `UnauthorizedAccessException`.

If `File.Delete` throws on the second path, earlier paths are already gone and `SaveChangesAsync` has not run. If every `TryDelete` returns false and `SaveChangesAsync` then succeeds, the rows are gone and the files remain.

Department deletion, **proven**, is the same shape:

- `DepartmentDetailPage.xaml.cs:232` calls `DepartmentService.DeleteAsync`.
- `DepartmentService.cs:292` calls `RemoveDepartmentAsync` before `SaveChangesAsync` at `:294`.
- `RemoveDepartmentAsync` (`DocumentLinkService.cs:97–100`) loads documents by `DepartmentId` and uses the same `RemoveRows` (`:167–177`).

`SyncDepartmentLogoAsync` (`DocumentLinkService.cs:63–86`) promotes into `departments/{departmentId}` through the same `LinkAsync`, including `RetireMissing`. `DepartmentService.CreateAsync` saves the department at `:130`, syncs the logo at `:131`, and saves again at `:132`, with no explicit transaction. `UpdateAsync` syncs at `:231` and saves at `:232`.

No page deletes a logo file directly.

Safe handling, as a constraint rather than a chosen design: the database commit that drops or replaces the reference must succeed before `File.Delete` of a path that a committed row still names. Today both hard-delete paths do the opposite.

### 4. Duplicate rows and repeated execution

**Proven:** `PersonnelDbContext.cs:604–618` defines no unique index on `StoredRelativePath` or `Sha256`. `LinkAsync` always executes `db.Documents.Add` at `DocumentLinkService.cs:147` after `Promote`, including when `Promote` returned an existing owner path (`FileStorageService.cs:100–103`). A retry after a successful move and a rolled-back commit therefore inserts another row for the same path.

The in-memory hash check (`DocumentLinkService.cs:118–127`) sees only documents loaded for that employee in that call. Two concurrent saves do not share that list. `Stage` and `Promote` allocate `Guid.NewGuid` (`FileStorageService.cs:107` and `:220`), so destination names do not collide. Content can.

Idempotency that can be evaluated without choosing:

- A unique filtered index on `StoredRelativePath` where `IsDeleted = 0` would reject a second committed row for one path. It would not recreate a file, and it would not by itself stop the delete-before-commit hole.
- A unique index on `(EmployeeId, Sha256)` where `IsDeleted = 0` would also reject two intentional copies of the same bytes (two uploads of one file). That may change current behavior. **PENDING ARCHITECT APPROVAL**.
- An idempotency key stored with the operation (client save id, or employee id plus person-file id plus content hash) lets a retry return the existing result instead of `Add`ing again. The key must be committed in the same transaction as the `Document` row or it does not survive the crash window.
- Hashing alone, as `ComputeHash` (`FileStorageService.cs:188–192`) already does, detects duplicates only inside one `SyncEmployeeAsync` call.

### 5. Is reconciliation after restart needed?

Yes, if orphaned or missing files should be visible after a crash. **Inferred**, because nothing runs at startup today.

What it can scan, **proven** inputs that exist now: files under `FileStorageService.Root` (`:56–62`), `Document` rows (`Document.cs:14–27`), `PersonFile.FileAddress` (`ChildEntities.cs:278`), `Department.LogoPath` (`Department.cs:16`), and interview paths (`PersonnelDbContext.cs:746–747`).

Safe to auto-fix, only under a future rule: none of the current code paths qualify. `DeleteUnreferenced` deletes every unreferenced file (`FileStorageService.cs:172–181`), including a `_staging/` file the user just picked and has not saved. Calling it on startup would delete in-progress uploads. That is not safe.

Safe to report only, with current evidence: a `_staging/` file referenced by no committed path; a committed path whose file is missing; a file under `employees/` or `departments/` referenced by no live row. Reporting does not delete a valid file. Auto-deleting any of those is **PENDING ARCHITECT APPROVAL**.

### 6. What must be stored to recover an incomplete operation

**Proven:** the database does not store an operation id, a staged path separate from the final path, a path waiting to be deleted, an attempt count, or an operation state. `Document` stores the final relative path, hash, size, type, owner ids, `CreatedAt`, `CreatedBy`, and `IsDeleted` (`Document.cs:16–27`).

To resume or compensate one replacement, a row committed with the business save would need at least: operation id, employee or department id, kind (promote or retire or hard-delete), state, staged relative path, final relative path, previous path that may be deleted only after the new path is durable, content hash, created and updated timestamps, and attempt count. An idempotency key belongs on that row if retries must be recognized. Without the previous path and the state, restart cannot know whether a delete is still owed or was already done.

This list is a requirement for guaranteed recovery. It is not a schema that has been approved.

## Proposed final architecture

**PROPOSAL - PENDING ARCHITECT APPROVAL. Not a decision.**

Keep SQL transactions for database rows only. After the database commit, perform file promotion and, only then, file delete. Record the intended file steps in a journal row inside that same database transaction. On startup, read the journal and compare the store to referenced paths. Report missing bytes. Do not delete a path that any committed row still names. Do not call `DeleteUnreferenced` as a startup sweep.

This is the shape of option C below. Options A and B remain open.

## Invariants

Proposed, not implemented:

- A path named by a committed `Document`, `PersonFile`, `LogoPath`, or interview path is not passed to `File.Delete` until a later committed row no longer names it and the replacement path, if any, exists on disk.
- Recovery does not point a committed row at a final path that was never written. A missing file is reported, not replaced with an empty file.
- `RetireMissing` does not delete bytes before the transaction that clears the reference commits.
- A retry does not insert a second live `Document` for a relative path that already has a live row.
- `_staging/` files with no committed reference are reported, not deleted, until an approved age or journal state says they were abandoned.
- Document history stays. Hard delete may remove rows only when the product still wants that. Soft delete continues to leave documents in place, matching `SoftDeleteAsync` (`EmployeeService.cs:498`).

## Failure recovery strategy

No crash was executed. The recovery column is a proposal.

| Point | Proven state | Proposed recovery |
| --- | --- | --- |
| Stage fails (`FileStorageService.cs:208–223`) | No new database row. Source file untouched if copy throws | User selects the file again. Nothing to resume |
| Promote fails (`FileStorageService.cs:111–114`) before the database transaction | Staging file should still be the source of the move if the move did not complete. Not proven for a partial move | Journal not yet committed. Leave the staging file. Do not delete the previous file |
| `RetireMissing` deletes the old file (`DocumentLinkService.cs:163`) and commit never happens (`EmployeeService.cs:246` or `:392`) | Database keeps the old path. Old bytes may be gone. New bytes may sit under `employees/` | Not recoverable to the old bytes. Prevention is to defer `TryDelete` until after commit. A journal of "delete old path" can still record the intent, but cannot restore deleted bytes |
| Assessment save fails inside the transaction (`EmployeeService.cs:245` or `:391`) | Same database transaction as the employee save. File side effects already happened | Same as a failed commit. No second file transaction exists |
| Commit fails after the move | Database uncommitted. Promoted file remains | Report the unreferenced promoted file. Do not delete it automatically |
| Crash after commit and before promote | Not the employee order. Promote is before commit. Department create can commit the department at `DepartmentService.cs:130` before promote at `:131` | Startup report: department logo path still staged or missing a `Document` row. Do not invent the file |
| `TryDelete` succeeds and `SaveChangesAsync` does not (`EmployeeService.cs:589`, `DepartmentService.cs:294`) | Rows remain. Files for the paths already deleted are gone | Not recoverable for those bytes. Defer the delete until after the row removal commits |
| Database delete commits and `TryDelete` returns false (`FileStorageService.cs:141`) | Rows gone. File remains | Report the unreferenced file. Auto-delete only if later approved |
| New file missing during update (`DocumentLinkService.cs:39–42`) | Save continues. Missing path is kept live, so a different old path can still be retired | Do not retire the previous document when the replacement file is absent |
| Two concurrent saves | No lock and no unique index | Journal row or unique live path makes the second insert fail or no-op. Not implemented |
| Retry | `Promote` no-ops when already under the owner folder, then `Add` runs again | Return the existing live row when path or idempotency key matches |
| Disk full, permission, missing directory | `CreateDirectory`, `Copy`, `Move`, or `Delete` throws (`FileStorageService.cs:109–114` and `:147`) | Leave the database uncommitted if the throw is before commit. Do not delete the other file in the handler. No such handler exists today |

## Outbox

An outbox or operation journal **is required to guarantee** crash recovery of promote and of deferred delete. A filesystem-to-database scan **is not sufficient** for that guarantee, because `Stage` (`FileStorageService.cs:81–84`) persists no operation. The scan **is sufficient** to report orphans and missing files after the fact.

Both can exist. Neither is approved.

## Background worker

This is a WPF desktop process. After a crash the process is not running, so a hosted worker cannot recover anything until the user starts the application. Startup reconciliation in that process is the point that actually runs after restart. A worker inside the open process can drain a journal after commit so the UI thread does not perform `File.Move`, but it is not required for crash recovery. While the application is closed, no worker runs. **PENDING ARCHITECT APPROVAL** whether post-commit file work is synchronous or an in-process queue.

## Possible schema changes

Description only. No migration is proposed for implementation.

- `DocumentOperation`: operation id, owner employee or department id, kind, state, idempotency key, staged relative path, final relative path, previous path pending delete, SHA-256, attempt count, created-at, updated-at. Insert or update it in the same transaction as the employee or department `SaveChangesAsync`.
- Unique index on `Document.StoredRelativePath` for rows with `IsDeleted = 0`. A unique index on `(EmployeeId, Sha256)` is a behavior change if two uploads of the same bytes must both be kept. **PENDING ARCHITECT APPROVAL**.
- No change to `PersonFile` is required for reporting. Recovery of a replacement needs the journal columns above because `FileAddress` is a single current path (`ChildEntities.cs:278`).

## Proposed implementation phases

Each phase is reviewable alone. None is approved.

1. Stop calling `TryDelete` from `RetireMissing` and `RemoveRows` before the database commit. Record the paths. This is the behavior change that protects a valid file. Tests must show the old file still exists when commit fails.
2. Make `LinkAsync` return an existing live row when the relative path is already stored, instead of `Add` at `DocumentLinkService.cs:147`.
3. Add the unique live-path index, described above, only after phase 2. Otherwise current retries would start failing.
4. Add `DocumentOperation` and write it in the employee and department transactions. Do not add a distributed transaction.
5. On WPF startup, report unreferenced `_staging/` files, missing referenced paths, and journal rows that are not complete. Do not delete.
6. Drain promote and deferred delete from the journal after commit. Only then is a file deleted, and only if no committed reference remains and the replacement exists.

## Open questions

**PENDING ARCHITECT APPROVAL**

- Is guaranteed completion of file promote and deferred delete required, or is a startup report enough?
- May two live documents for one employee share one SHA-256?
- May startup ever delete an unreferenced `_staging/` file, and after what age?
- Are interview files in `employees/{id}/interviews` in scope for the same journal? Hard delete does not remove them today.
- Does department logo follow the same phases as employee files?
- Is post-commit file work synchronous on the UI thread or an in-process queue?
