# W30 safe publication protocol

Option C is unchanged. This protocol replaces the idea that a lease check immediately before `File.Move` or `File.Delete` makes a filesystem call safe. A process can pass that check and then stall until its lease has expired. The call that follows must still be incapable of publishing a partial file or of destroying a file a newer attempt has published.

`FinalRelativePath` stays the immutable path allocated in the primary transaction. Retries do not allocate a second final name. Attempt identity lives only in a temporary name.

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
2. Otherwise create the attempt file with `FileMode.CreateNew` and `FileShare.None`. `CreateNew` fails if that exact attempt name exists. A different `LeaseVersion` is a different name.
3. Write every byte. `Flush(flushToDisk: true)`. Close the handle.
4. Read the attempt file back and compute SHA-256. When it does not equal `ContentHash`, delete only this attempt name and stop this pass. Do not touch `FinalRelativePath`, the staged file, or any other `.partial`.

A crash during the write leaves a partial `.partial` file. That name is not `FinalRelativePath`. No committed column stores it. Readers of the active reference still see the previous file, or no file.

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

After a successful rename, write `{FinalRelativePath}.meta.json` with `FileMode.CreateNew`. If that sidecar exists, leave it. Do not run `MoveMeta` (`FileStorageService.cs:333–334`), which deletes an existing sidecar first.

## Two attempts and a late stale attempt

Each attempt writes only the `.partial` name that contains the `LeaseVersion` it captured at claim. A newer claim has a larger version and a different file. The stale process cannot open the newer attempt file with `CreateNew` on its own name, and it has no wildcard delete.

Both attempts hash-verify against the same `ContentHash` before rename. The first `MoveFileEx` to an absent final name wins. The second receives `ERROR_ALREADY_EXISTS`, hashes the winner, and continues when the hash matches. Neither call includes replace-if-exists, so the loser cannot change the winner's bytes.

A stale process that resumes after the final file is valid takes the already-published branch and does not rename over it. Its later SQL update matches zero rows because `LeaseVersion` has moved. It cannot mark `Promoted` for itself. The current lease holder does that.

## Deletes

Lease fencing stops a stale process from committing a state change. It does not stop a `File.Delete` that the process already decided to run. Deletes therefore follow a different rule.

A process may delete only an exact path stored on the item: `PendingDeletePath` or `StagedRelativePath`. The path must not equal `FinalRelativePath` and must not end in `.partial`. There is no directory sweep. `DeleteUnreferenced` (`FileStorageService.cs:161`) stays unused.

`PendingDeletePath` and `StagedRelativePath` are removed only while the SQL session holds `sp_getapplock` on `hr-file:{relative path}` (exclusive, session scope, 10 second timeout) and an exclusive handle on that file:

1. Take the applock. On timeout, skip the delete and retry the item later.
2. Open the file `FileShare.None`. On `ERROR_SHARING_VIOLATION`, release the applock and retry later. Do not force the handle closed.
3. While the handle and the applock are held, query committed references (`Document.StoredRelativePath`, `PersonFile.FileAddress`, `Department.LogoPath`, `InterviewRecord.TranscriptPath`, `InterviewRecord.AudioPath`). Any live reference cancels the delete. Close the handle. Release the applock.
4. When nothing references the path, mark the open handle delete-on-close and close it. The exclusive share blocks another opener until the handle closes. A new journal save that wants to store this same path must take the same applock first and must see the file present. It therefore either waits and then observes the delete, or it inserts the reference before the deleter acquires the lock. In the second order the deleter's query sees the reference and does not delete.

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

## What this does not change

The primary transaction, the employee and self-assessment boundary, the aggregate lock, and the rule that a committed column never stores `_staging/` stay as already specified. `FinalRelativePath` does not become a versioned public path.
