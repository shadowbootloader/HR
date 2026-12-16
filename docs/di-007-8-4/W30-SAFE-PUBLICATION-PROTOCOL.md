# W30 safe publication protocol

Option C is unchanged. This protocol replaces the idea that a lease check immediately before `File.Move` or `File.Delete` makes a filesystem call safe. A process can pass that check and then stall until its lease has expired. The call that follows must still be incapable of publishing a partial file or of destroying a file a newer attempt has published.

The primary transaction stores `FinalRelativePath` as `{ownerFolder}/{ItemId:N}{extension}` before any publication. A later reuse transaction may replace that stored path only when it also commits the active reference to a verified existing file. A rollback of the reuse transaction leaves the item path in place. Retries do not allocate a second item id. Attempt identity lives only in a temporary name.

## Storage root this code actually uses

`FileStorageService` documents the root as a local path or a network share (`FileStorageService.cs:24–26`). `Load` (`:64–78`) takes `HR_FILE_STORAGE`, then `FileStorage:RootPath` from `appsettings.json` beside the executable (`:337–347`; the shipped value is empty, `HR/appsettings.json:5–7`), then `CommonApplicationData\HRSuite\files`. `Path.GetFullPath` (`:56`) accepts a UNC root. There is no SMB-specific branch.

`Promote` (`:111–114`) calls `File.Move(full, destination)` when the source is under that root, and `File.Copy(..., overwrite: false)` when it is not. The two-argument `File.Move` does not replace an existing destination. `MoveMeta` (`:333–334`) does delete an existing sidecar before moving. The publication protocol does not use `Promote` or `MoveMeta` for a journal item.

Default root is a local directory. A configured UNC root is a share. Both are in scope because the code already allows both. A non-Windows file server is not a supported target.

## Attempt file

For promote item `ItemId` and the `LeaseVersion` captured when this process claimed the group, the attempt file is:

`{directory of FinalRelativePath}/{ItemId:N}.{LeaseVersion}.partial`

It is created in the destination directory, on the same volume as the final name. The final name is `{directory}/{ItemId:N}{extension}` and does not end in `.partial`. The two names are never equal.

`_staging/` may sit on another volume if an administrator mounts a junction inside the root. The attempt file is not written there. The staged bytes are read and written into the destination directory. Publication never moves from `_staging/` onto the final name.

## Write, flush, hash

1. If `FinalRelativePath` already exists, hash it. When the hash equals `ContentHash`, do not write and do not move. The item may become `Promoted`. When the hash differs, stop at `NeedsManualAttention`. Do not delete or replace that file.
2. Otherwise look only at this attempt name. `FileMode.CreateNew` is used when the name is absent. When `{ItemId}.{LeaseVersion}.partial` already exists, follow the same-lease section. Do not fail the item because `CreateNew` would throw. A different `LeaseVersion` is never opened for replace.
3. A new or replaced attempt file: write every byte, `Flush(flushToDisk: true)`, close the handle.
4. Read that attempt file back and compute SHA-256. When it does not equal `ContentHash`, delete only this attempt name after an exclusive open of that exact name, then write it again on a later pass of this same lease. Do not touch `FinalRelativePath`, the staged file, or any other `.partial`.

A crash during the write leaves a partial `.partial` file. That name is not `FinalRelativePath`. No committed column stores it. Readers of the active reference still see the previous file, or no file.

## Same lease, existing attempt file

`CreateNew` throws when the attempt file is already there. A retry inside the same lease, or a retry after a transient error that did not increment `LeaseVersion`, must continue.

The caller is the process that holds this group at this `LeaseVersion`. The only name it may replace is `{directory}/{ItemId:N}.{that LeaseVersion}.partial`.

1. Try to open that exact name with `FileMode.Open`, `FileShare.None`. `DeleteOnClose` is not set.
2. Sharing violation: another handle still has it. Leave the file. Retry this pass later. Do not delete it and do not create a second name for this version.
3. The exclusive open succeeds. Compare length with the staged source length and compute SHA-256.
4. Length and hash both match `ContentHash`: close the handle without deleting. Reuse this file for the no-overwrite rename.
5. Length or hash does not match: this lease owns this name. Close is not enough to abandon it. Set delete-on-close on this handle only, close it, then write a new file at the same name with `CreateNew`. No other `LeaseVersion` is deleted.

A cleanup pass still deletes only a `.partial` whose version is strictly older than the current lease, and only when that older name is not locked. The live lease does not use that cleanup to remove its own attempt file.

## Sidecar after publication

`FileStorageService.MoveMeta` (`FileStorageService.cs:333–334`) deletes an existing sidecar and is not used.

After the data file rename succeeds, the sidecar is `{FinalRelativePath}.meta.json`. Its expected `Sha256` is `ContentHash`. Original name, content type, and size come from the journal item.

- Sidecar absent: write `{FinalRelativePath}.meta.json.{LeaseVersion}.partial`, flush, and `File.Move` it onto the sidecar name with `overwrite: false`. `ERROR_ALREADY_EXISTS` means another writer created it. Read that file. Do not replace it.
- Sidecar present and `Sha256` equals `ContentHash`, and original name, content type, and size match the journal item: leave it. This is the retry after a crash between the data-file rename and the sidecar write.
- Sidecar present and any of those fields differ: `NeedsManualAttention`. Do not overwrite and do not delete the data file.

A crash after the data file is at `FinalRelativePath` and before the sidecar exists is recovered by the next pass of the same rules. The data file is already the hash source. The sidecar is derived. Readers that lack a sidecar recompute the hash from the file (`FileStorageService.Describe`, `:237`).

## Publication

Publication is `File.Move(attemptPath, FinalRelativePath, overwrite: false)`.

On Windows this is `MoveFileEx` without `MOVEFILE_REPLACE_EXISTING` and without `MOVEFILE_COPY_ALLOWED`. Evaluated alternatives:

| Call | Result |
| --- | --- |
| `MoveFileEx` without `MOVEFILE_REPLACE_EXISTING` | Same-volume rename is one metadata update. Readers see the old name or the new name, not a half-written final file. If the final name exists, the call fails with `ERROR_ALREADY_EXISTS` (183) and the attempt file stays. This is the publication call. |
| `File.Move(source, dest, overwrite: false)` | The .NET wrapper for that flag combination. Required form. |
| `File.Move` two-argument, as in `FileStorageService.cs:112` | Also refuses to replace. Not used here because journal publication must pass `overwrite: false` explicitly and must not fall through to `File.Copy`. |
| `File.Copy(..., overwrite: false)` onto the final name | Not atomic. A crash leaves a short file at the final name. Forbidden. |
| `CreateHardLink` then delete the attempt name | Fails with `ERROR_ALREADY_EXISTS` when the final name exists, which is safe, but a crash between the link and the delete leaves two names. Rename is one operation. Hard links are not the publication step. |
| `ReplaceFile` or `MOVEFILE_REPLACE_EXISTING` | Replaces an existing final file. Forbidden. |

If `Move` returns `ERROR_ALREADY_EXISTS`, hash the file that is already at `FinalRelativePath`. A match is idempotent success. A mismatch is `NeedsManualAttention` and the attempt file is left for inspection. The existing final file stays.

If `Move` returns `ERROR_NOT_SAME_DEVICE` (17), the attempt file was not in the destination directory. Do not copy onto the final name. Fail the attempt.

`ERROR_SHARING_VIOLATION` (32) from an indexer or antivirus is a retryable failure. The final name is unchanged. The attempt count increases. The attempt file stays.

The sidecar rules are in the section above. Do not run `MoveMeta`.

## Two attempts and a late stale attempt

Each attempt writes only the `.partial` name that contains the `LeaseVersion` it captured at claim. A newer claim has a larger version and a different file. The stale process cannot open the newer attempt file with `CreateNew` on its own name, and it has no wildcard delete.

Both attempts hash-verify against the same `ContentHash` before rename. The first `MoveFileEx` to an absent final name wins. The second receives `ERROR_ALREADY_EXISTS`, hashes the winner, and continues when the hash matches. Neither call includes replace-if-exists, so the loser cannot change the winner's bytes.

A stale process that resumes after the final file is valid takes the already-published branch and does not rename over it. Its later SQL update matches zero rows because `LeaseVersion` has moved. It cannot mark `Promoted` for itself. The current lease holder does that.

## v1 canonical path

A path may be locked, published, reused, or deleted by the processor only when the canonical form is all of the following:

- Relative. No drive letter, no UNC prefix, no leading or trailing `/`.
- Separators are `/` only. `\` is rewritten to `/` before the check. No empty segment and no `//`.
- Every character is in `[a-z0-9/_.-]`. ASCII `A-Z` is rewritten to `a-z` before that check. That is the only case fold.
- No segment is `.` or `..`. No segment ends with `.`. No segment is a Windows device name, and no segment's stem before the extension is one: `con`, `prn`, `aux`, `nul`, `com1` through `com9`, `lpt1` through `lpt9`.
- Length is 1 to 500 characters, the mapped maximum on `StoredRelativePath` (`PersonnelDbContext.cs:609`), `FileAddress` (`:593`), `LogoPath` (`:258`), and the interview paths (`:746–747`).

The applock resource is `hr-file:` plus that canonical string. `sp_getapplock` allows 255 characters. When the prefixed form is longer, both sides use `hr-file#` plus the SHA-256 hex of the canonical string. They do not lock a truncated prefix.

Anything else is a legacy path: a character outside that set, a non-ASCII character, a control character, an absolute or UNC path, a bad segment, or a Unicode form whose NTFS equality is not this ASCII fold. It is not rewritten, not NFC-folded, and not given a lock key that could match a different spelling. Startup and the cutover scan list those committed references. The processor does not delete them, does not same-hash-reuse them, and does not switch a reference onto or off them. The file and the current reference stay. The scan row is `NeedsManualAttention` for inspection. No bytes are removed to make the scan quiet.

## Reference commit

Every writer of an active path uses this order. The writers are `PersonFile.FileAddress`, `Document.StoredRelativePath`, `Department.LogoPath` (after cutover, `LogoStoredPath`), `InterviewRecord.TranscriptPath`, `InterviewRecord.AudioPath`, same-hash reuse (`DocumentLinkService.cs:122–127`), and any recovery step that changes one of those columns.

1. Begin the SQL transaction.
2. Acquire the exclusive canonical applock, `@LockOwner = Transaction`, for every path this transaction will store. Sort the resource strings by ordinal and acquire in that order. Timeout is 10000 milliseconds. Any code other than 0 or 1 rolls the transaction back.
3. For each path about to be stored, the file must exist under the store root and its SHA-256 must equal the journal `ContentHash`. This read happens after the lock and before the column write.
4. Write the column, and the `Document` row when this transaction inserts one.
5. Commit. That releases the transaction applock.

The existing active reference is not updated when step 3 fails, because the transaction rolls back.

| Step 3 result | This transaction | Journal from the primary commit | Next step |
| --- | --- | --- | --- |
| File absent, staged bytes still match `ContentHash` | Rolls back. No reference write | Still `AwaitingPromotion`. `FinalRelativePath` is still `{owner}/{ItemId:N}{ext}` | The in-process processor publishes that path. No user retry. The missing path is not recreated |
| File absent, staged bytes missing or wrong | Rolls back. No reference write | A following short transaction sets `NeedsManualAttention` | No publication. No new file at the old path |
| File present, hash differs | Rolls back. No reference write | A following short transaction sets `NeedsManualAttention` | The file is not replaced. The previous column value stays |

The business save is not this transaction. `EmployeeService.CreateAsync` and `UpdateAsync` commit the employee, the self-assessment, and the journal item in `EmployeeService.cs:241–246` and `:388–392` before the processor runs the check above. `DepartmentService.CreateAsync` (`:130–132`) and `UpdateAsync` (`:231–232`) likewise commit the journal with the department row before that check. Rolling back the check does not remove that journal item. There is no durable journal row to recover if the primary commit itself never happened.

## Same-hash reuse

`LinkAsync` (`DocumentLinkService.cs:103`) is private. Production callers are `SyncEmployeeAsync` (`:45`) and `SyncDepartmentLogoAsync` (`:72`). Those are called from `EmployeeService.CreateAsync` (`EmployeeService.cs:237`), `UpdateAsync` (`:384`), `DepartmentService.CreateAsync` (`DepartmentService.cs:131`), and `UpdateAsync` (`:231`). Today the duplicate-hash branch (`DocumentLinkService.cs:122–127`) runs before the caller's `SaveChanges`, and it `TryDelete`s the staged file at `:125` before that commit. The new design does not do that.

The primary commit always inserts one `Promote` item in `AwaitingPromotion` with `FinalRelativePath` already `{ownerFolder}/{ItemId:N}{ext}`. `ownerFolder` is the same string `LinkAsync` receives: `employees/{employeeId:N}` or `departments/{departmentId}`. The active reference is not switched in that commit. The same idempotency key returns that group and that item id. It does not insert a second group or a second destination.

The in-process processor then opens a second transaction. It looks for a live `Document` for that owner with the same SHA-256, which is today's `MatchingPath` call (`:118–120`). When none exists, it commits nothing and publishes the stored item path.

When a candidate exists, this transaction is the reuse attempt:

1. Begin.
2. Exclusive transaction applock on the candidate path.
3. The file must exist and its SHA-256 must equal `ContentHash`.
4. On a match: set `FinalRelativePath` to that existing path, point the active column at it, do not `Documents.Add` (`:147` is not used), set the staged path as pending deletion, and commit `ReferenceSwitched` directly from `AwaitingPromotion`. `Promoted` is not written. The existing file stays. A second live `Document` is not created.
5. On a miss: roll back this transaction only. The primary journal item is still committed and still `AwaitingPromotion`. `ReferenceSwitched` is not stored. `FinalRelativePath` is still the item path. The active column is unchanged.

After a miss with valid staged bytes, the same processor publishes `{owner}/{ItemId:N}{ext}`. That is automatic. The user does not click save again. No other component inserts a replacement group. After a miss with missing or wrong staged bytes, or a hash mismatch on the candidate, the processor's next transaction sets `NeedsManualAttention` and does not publish.

A delete that holds the candidate lock first unlinks the file, then this transaction reaches step 3, sees the file gone, and rolls back. A writer that holds the lock first and commits the matching reference causes the delete's later check to see the row and leave the file.

## Deletes

Lease fencing stops a stale process from committing a state change. It does not stop a `File.Delete` that the process already decided to run. Deletes therefore follow the sequence below, which is the same sequence as `W30-W31-FINAL-CLOSURE-ADDENDUM.md`.

A process may delete only an exact path stored on the item: `PendingDeletePath` or `StagedRelativePath`. The path must not equal `FinalRelativePath` and must not end in `.partial`. There is no directory sweep. `DeleteUnreferenced` (`FileStorageService.cs:161`) stays unused.

1. Acquire the canonical applock (session owner). On timeout, do not open the file and do not delete. Retry the item later.
2. Open the path with `FileShare.None`. `FileOptions.DeleteOnClose` is not set. On `ERROR_SHARING_VIOLATION`, release the applock and retry later. Do not force the handle closed.
3. The file is already absent: re-check references under the applock. No live reference means this delete is already done. A live reference means do not invent a file. Release the applock. `NeedsManualAttention` only when this item still required the bytes and the reference check is not empty while the file is gone. An already-absent unreferenced file completes the delete item.
4. While the exclusive handle and the applock are both held, query committed `Document.StoredRelativePath`, `PersonFile.FileAddress`, `Department.LogoPath` (after cutover, `LogoStoredPath`), `InterviewRecord.TranscriptPath`, and `InterviewRecord.AudioPath` for this normalized path.
5. A live reference exists: close the handle without delete-on-close. Then release the applock. Do not delete.
6. No live reference exists: keep both the handle and the applock. Set the delete disposition (`SetFileInformationByHandle` / `FileDispositionInfo`, or the runtime equivalent of delete-on-close) on that handle. Close the handle so the file is unlinked. Only then `sp_releaseapplock`.

A new reference cannot commit between step 4 and step 6. The writer is inside its own transaction, holds this same exclusive resource, and runs the hash check in the reference-commit section before it updates the column. It blocks until step 6 has released the lock, which is after the unlink. Step 3 of that writer then sees the file gone and rolls back. The previous reference stays. Nothing is written at the deleted path. If the writer acquired the lock first and committed after a matching hash, the deleter waits, then step 4 sees the reference and step 5 does not delete.

The SQL connection dropping releases the session applock. If the disposition was not set, process exit closes the handle and the file remains. If the disposition was set and the process dies before close, Windows closes the handle and the file is unlinked. The next pass sees an absent unreferenced file and completes. There is no second delete.

Staging bytes are deleted only after `FinalRelativePath` exists and matches `ContentHash`. A missing staged file plus a valid final file is success for a later attempt. A stalled delete of staging cannot remove the final file, because the path it holds is the staged path.

The old committed file and the new final file are different paths, so a stale delete aimed at `PendingDeletePath` is not a delete of the published file.

Cleanup of crash leftovers deletes one exact path: `{directory}/{ItemId:N}.{version}.partial` for a version strictly less than the current `LeaseVersion`, and only by the process that holds the current lease. `ERROR_SHARING_VIOLATION` means a stalled writer still has that old attempt open. Leave the file. Do not delete the current version's attempt file in cleanup, and do not delete `FinalRelativePath`.

A frozen process that still holds the applock and the exclusive handle blocks reuse of that one path until its SQL connection drops and Windows closes the handle. That is a stall. It is not a partial final file and it is not a delete of a path that gained a reference while the lock was held.

## Filesystem cases

**Same volume.** The attempt file and `FinalRelativePath` are in one directory. NTFS rename of a closed file inside one volume is atomic. `MOVEFILE_COPY_ALLOWED` is not set, so a cross-volume move fails instead of becoming a copy.

**Cross volume.** Reading `_staging/` and writing the attempt file in the destination directory removes the cross-volume publication. The staged file stays until the final hash matches.

**Local NTFS.** The default `CommonApplicationData` root is this case.

**SMB.** A UNC root is allowed by `Load`. Publication is still a server-side rename of a fully written file when the share is NTFS hosted by Windows. `ERROR_ALREADY_EXISTS` and `ERROR_SHARING_VIOLATION` are the expected conflicts. Flush over SMB asks the server to flush; a server crash can lose an unwritten attempt file. The final name was not published, and the staged file is still the source. A non-Windows server is unsupported. There is no fallback that copies onto the final name, so a server that cannot rename still cannot leave a short file at `FinalRelativePath` through this protocol.

## Crash windows

| Window | Database | Files | Recovery |
| --- | --- | --- | --- |
| W30a. Crash during the attempt write | `AwaitingPromotion`. `FinalRelativePath` unchanged | Partial `.partial` for this version. Final name absent. Previous file intact | Next claim uses a new version. It does not publish the partial. It may delete the old `.partial` only when that name is not locked |
| W30b. Attempt file complete, rename not called | `AwaitingPromotion` | Full attempt file, hash matches. Final name absent | Current holder renames that version or writes its own, then `Move` without replace |
| W30c. Rename succeeded, `Promoted` not committed | `AwaitingPromotion` | Final name has the hash. Attempt name is gone | Hash match. Mark `Promoted`. Do not write again |
| W30d. Second attempt loses the rename | `AwaitingPromotion` until the holder updates it | One final file | Loser hashes it and stops filesystem work. Its SQL update matches zero rows if its lease is stale |
| W30e. Final name exists with the wrong hash | Moves to `NeedsManualAttention` | Existing bytes kept | No replace. Alert |
| W30f. Stale process deletes after the new file is published | Stale SQL update matches zero rows | `PendingDeletePath` removed only through the applock protocol. Final name not in that path | Published file remains |
| W30g. Cleanup versus a stalled writer | Current lease held by the new claimant | Old `.partial` still open | Sharing violation. File left in place |
| W30h. Staged file already removed, final hash matches | `Promoted` or later | Final file present | Idempotent success |
| W30i. Same lease retries and the attempt file exists | `AwaitingPromotion` | Matching partial is reused. A mismatched partial of this version only is replaced after an exclusive open | No `CreateNew` failure loop. Other versions untouched |
| W30j. Data file published, sidecar missing | `AwaitingPromotion` or `Promoted` | Final bytes match. `.meta.json` absent or already matching | Write the sidecar with no-overwrite. A conflicting sidecar is `NeedsManualAttention` and is not replaced |
| W30k. Crash after delete disposition, before handle close | Delete item still open | Windows unlinks on process exit | Next pass finds the file absent and no reference. Item completes |

## Not tested

The NTFS and SMB behavior in this file is a design specification. It has not been executed on a volume or a share. Acceptance tests are listed in `RECOVERY-FAILURE-TEST-PLAN.md` and are required before production rollout.

## What this does not change

The primary transaction, the employee and self-assessment boundary, the aggregate lock, and the rule that a committed column never stores `_staging/` stay as already specified. `FinalRelativePath` does not become a versioned public path.
