# W30 / W31 final closure addendum

Option C is unchanged. This addendum closes the review findings on the 8.4.2 design. The filesystem sequence in `W30-SAFE-PUBLICATION-PROTOCOL.md` and the cutover sequence in `W31-COMPATIBILITY-AND-CUTOVER.md` are the same sequences as this file. None of the behaviors below have been executed.

## Part A. W30

### A1. Committed reference paths

A committed reference is a value stored by a successful `SaveChanges`. In-memory assignment is listed so the lock is taken at the save, not at the picker.

| Path | What changes | File call | When it becomes committed |
| --- | --- | --- | --- |
| `EmployeeService.CreateAsync` | `SyncEmployeeAsync` then the employee transaction | `EmployeeService.cs:237`, transaction `:241–246` | `SaveChangesAsync` `:243` after the `Document` query at `DocumentLinkService.cs:29` |
| `EmployeeService.UpdateAsync` | Same sync, then update transaction | `:384`, `:388–392` | `SaveChangesAsync` `:389` |
| `DocumentLinkService.SyncEmployeeAsync` | Sets `PersonFile.FileAddress` from `LinkAsync` | `:55` | Only if the caller then saves |
| `DocumentLinkService.LinkAsync` | New `Document.StoredRelativePath` | `:139`, `Add` `:147` | Same save |
| `DocumentLinkService.RetireMissing` | `Document.IsDeleted` | `:161` | Same save. `TryDelete` at `:163` is the legacy file call |
| `EmployeeService.HardDeleteAsync` | Removes `PersonFile` rows and the employee | `RemoveEmployeeAsync` `:555`, `RemoveRange` `:570`, `SaveChangesAsync` `:589` | `:589`, after the `Document` query at `DocumentLinkService.cs:93` |
| `DocumentLinkService.RemoveRows` | `RemoveRange` then `TryDelete` | `:175`, `:177` | The caller's `SaveChanges` |
| `DepartmentService.CreateAsync` | Inserts `Department.LogoPath` | `:130`, then sync `:131` | `:130` commits `LogoPath` before the `Document` query at `DocumentLinkService.cs:65` |
| `DepartmentService.UpdateAsync` | Assigns `LogoPath`, syncs, saves | `:180`, `:231`, `:232` | `:232`, after the `Document` query |
| `DocumentLinkService.SyncDepartmentLogoAsync` | Sets `LogoPath` from `LinkAsync` | `:83` | The department save |
| `DepartmentService.DeleteAsync` | Removes the department after `RemoveDepartmentAsync` | `:292–294`. UI caller `DepartmentDetailPage.xaml.cs:232` | `:294`, after `Document` query `DocumentLinkService.cs:99` |
| `InterviewService.ReplaceAsync` | Writes `TranscriptPath` and `AudioPath` | Query `:47`, assign `:60–61`, `SaveChangesAsync` `:65` | `:65` |
| `InterviewInfo` save | Calls `ReplaceAsync` | `InterviewInfo.xaml.cs:43` | That save |
| `PersonFileChildMapper.AddIfAny` | In-memory `FileAddress` | `PersonFileChildMapper.cs:55` | Only `EmployeeService` save |
| `AddDepartmentPage` | In-memory `LogoPath` | `AddDepartmentPage.xaml.cs:219` | Only `DepartmentService` save |
| `InterviewInfo` drafts | In-memory paths | `InterviewInfo.xaml.cs:73–74` | Only `ReplaceAsync` |

`ImagePicker.Choose` (`ImagePicker.cs:60`) and the interview pickers (`InterviewInfo.xaml.cs:51`, `:58`) call `Stage` only. They do not commit a reference. Read-only `FullPath` calls are not reference writers: `ImagePicker.cs:30`, `EmployeOverview.xaml.cs:130`, `DocumentLinkService.cs:39` and `:114`, `InterviewService.cs:71`.

The journal step that switches a reference (step 5) and the same-hash reuse write (`DocumentLinkService.cs:122–127`) are the new writers. They take the applock below before the column changes. Legacy `Promote` and `TryDelete` are not the post-cutover path.

### A2. One lock identity

The canonical alphabet and the applock resource are defined in `W30-SAFE-PUBLICATION-PROTOCOL.md`. ASCII `A-Z` becomes `a-z`. No other fold is applied. A path that is not in `[a-z0-9/_.-]`, or that has an empty segment, `..`, a trailing dot, a reserved device name, a leading or trailing slash, or more than 500 characters, is legacy. It is not given a folded lock key. Startup and the cutover scan mark it `NeedsManualAttention`. The processor does not delete, reuse, or retarget it. The file and the stored reference stay.

`@LockMode` is `Exclusive`. Reference writes use `@LockOwner = Transaction`. Deletes use `@LockOwner = Session`. `@LockTimeout` is 10000 milliseconds. Codes other than 0 or 1 abort the operation with no unlink and no column change.

Several paths in one transaction are sorted by the resource string, ordinal, and locked in that order. A delete of many files locks one path, finishes it, releases it, then takes the next. It does not hold one lock while waiting out of order for another.

### A3. No reference between the check and the unlink

1. The deleter acquires the session applock.
2. It opens `FileShare.None` without delete-on-close.
3. It queries live references while holding both.
4. A live reference: close the handle with no disposition, then release the applock. No delete.
5. No live reference: set the delete disposition on that handle, close the handle (the file is unlinked), then release the applock.

A writer of `PersonFile.FileAddress`, `Document.StoredRelativePath`, `Department.LogoPath` / `LogoStoredPath`, `InterviewRecord.TranscriptPath`, `InterviewRecord.AudioPath`, a same-hash reuse (`DocumentLinkService.cs:122–127`), or a recovery switch uses one order: begin the transaction, take the exclusive transaction applock, hash the file that is about to be stored, write the column only when the hash equals `ContentHash`, then commit. If the deleter is in steps 1–5, the writer waits. The lock is released only after the unlink, so the writer's hash check then fails and the transaction rolls back. The previous reference stays. The missing path is not recreated. When the staged bytes still match, a reuse target that disappeared stays recoverable and a new promotion uses `{owner}/{ItemId}{ext}`. When the staged bytes are missing, or the file is present with a different hash, the item is `NeedsManualAttention`. If the writer acquired the lock first and committed after a matching hash, the deleter waits and its reference query sees the row and does not delete.

### A4. Handle failures

| Event | Result |
| --- | --- |
| Sharing violation on open | Release the applock. Do not delete. Retry the item later |
| File already absent, no live reference | Delete is already done. Release the applock. Complete the item |
| File already absent, a live reference exists | Do not create a file. Release the applock. Do not complete a delete that would hide a live reference |
| SQL connection drops before disposition | Session lock ends. Handle close does not unlink. File remains. Later pass retries |
| Process dies after disposition and before close | Windows closes the handle and unlinks. The lock ends with the session. The next pass sees an absent, unreferenced file and completes |

### A5. Same-lease partial and sidecar

A retry that still holds `LeaseVersion` N and finds `{ItemId}.N.partial` does not fail because `CreateNew` would throw.

Exclusive-open that name. Sharing violation: leave it, retry later. Length and SHA-256 match: reuse it for the no-overwrite rename. They do not match: delete-on-close that handle only, then write the same name again. No other version's file is deleted.

If the data file is already at `FinalRelativePath` and the hash matches, a missing sidecar is written by a no-overwrite move of a temporary sidecar. An existing sidecar whose hash or other stored fields differ from the journal item is `NeedsManualAttention` and is not replaced. `MoveMeta` (`FileStorageService.cs:333–334`) is not used.

These NTFS and Windows-SMB rules have not been tested.

## Part B. W31

### B1. Maintenance cutover

1. Stop every HR process, including a frozen one. The process list shows none.
2. Confirm zero SQL sessions for this application (`sys.dm_exec_sessions`) and no HR handle on the file root. Record both lists.
3. Restricted database access, or disabled client logins, and a paused UNC share if the root is a share. The admin session stays.
4. In one SQL transaction, rename `Document` to `DocumentFile` (`PersonnelDbContext.cs:606`), `InterviewRecord` to `InterviewRecordFile` (`:742`), and `Department.LogoPath` to `LogoStoredPath` (`:258`).
5. Run the new build's probe: the three new names exist and `dbo.Document` does not.
6. Restore access only after the probe succeeds. The feature flag stays off until a separate explicit step.

### B2. Why the rename does not stop a frozen process

`SyncEmployeeAsync` has already finished the query at `DocumentLinkService.cs:29` before `Promote` at `:130` or `TryDelete` at `:163`. `ReplaceAsync` has already finished `InterviewService.cs:47` before `Promote` at `:73`. Those file calls do not send the table name again. Renaming the table does not cancel a thread that is past the query.

Stopping the process in B1 step 1, checking zero sessions in step 2, and blocking new connections in step 3 removes that thread before the rename. An offline executable that was not running fails its next query after access returns. It does not resume a pre-rename file call.

### B3. File calls and SQL order

| Call | SQL first? | After cutover |
| --- | --- | --- |
| `Stage` / `CopyInto` (`FileStorageService.cs:81–84`, `:223`) from `ImagePicker.cs:60` and `InterviewInfo.xaml.cs:51`, `:58` | No SQL | Still copies a new `_staging/{guid}` with `overwrite: false`. Does not modify a committed path |
| `EmployeeService.CreateAsync` / `UpdateAsync` via `SyncEmployeeAsync` | `Document` query `:29` before `:130`, `:125`, `:163` | Query throws. No move, copy, or delete. Create never reaches `:243` |
| `HardDeleteAsync` via `RemoveEmployeeAsync` | Query `:93` before `TryDelete` `:177` | Query throws. No delete |
| `DepartmentService.CreateAsync` | Insert at `:130` includes `LogoPath`, then the `Document` query | `LogoPath` rename fails the insert (`DbUpdateException` at `:135`). No file call. Document rename alone would be after that insert |
| `DepartmentService.UpdateAsync` | Query inside sync `:65` before `SaveChanges` `:232` and before promote | Query throws. In-memory `LogoPath` at `:180` is not saved |
| `DepartmentService.DeleteAsync` | Query `:99` before `:177` | Query throws. No delete |
| `InterviewService.ReplaceAsync` / `Promote` | Query `:47` before `:60–61`, `:73`, `File.Move` `:112`, `File.Copy` `:114`, `MoveMeta` `:333–334`, `SaveChanges` `:65` | Query throws. No file call |
| `DeleteUnreferenced` (`FileStorageService.cs:179`) | None | No production caller (`FileStorageTests.cs:49` only) |

### B4. Failures during the window

A rename transaction that errors or whose admin connection drops rolls back if it had not committed, and stays committed if it had. The operator reads `OBJECT_ID` and `COL_LENGTH` before retrying. There is no automatic rename back to `Document`, `InterviewRecord`, or `LogoPath`.

Probe failure leaves access disabled and the flag off.

An old client after access returns sees the SQL error on the paths in B3. Users are told to open the new build. That attempt has not deleted a committed file.

## Part C. Decision record

| Topic | Record |
| --- | --- |
| W30 | Specified. Attempt file, no-overwrite publish, canonical ASCII path, hash check under the transaction applock before any reference commit, handle held through unlink, same-lease partial reuse, sidecar recovery. Not tested |
| W31 | Specified. Maintenance stop, session check, and access block are required before the rename. The rename is not a substitute for stopping a process that has already passed its query. Not tested |
| Mandatory for v1 | The protocol in `W30-SAFE-PUBLICATION-PROTOCOL.md`, the procedure in Part B1, the three renames, probe before restoring access, no automatic return to the old names, flag off after cutover still uses W30 |
| Deferred | Central file service. Heartbeat or assembly version as proof every old file on disk is gone. Non-Windows file servers |
| Implementation blockers | Architect acceptance of this addendum. The acceptance tests below have not been run. No production binary contains this protocol |
| Tests required before rollout | Same-volume NTFS: partial reuse, no-overwrite lose, sidecar gap, applock order around delete. Windows-hosted NTFS SMB, if a UNC root is used: the same cases plus sharing violation. Isolated database `HR_TEST_SQL_RECOVERY`: rename transaction rollback, probe failure leaves access unchanged, old query throws before `Promote`. Not `SqlServerFixture` |

**PENDING ARCHITECT APPROVAL:** an operator action other than `RetryPromotion`, `ConfirmPromoted`, and `RetryPhysicalDelete`.

A path outside the v1 alphabet is not folded into another lock key. The file and the existing reference stay, and the scan routes it to `NeedsManualAttention`.
